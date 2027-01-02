using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-dependency Native AOT OpenGL ES 3.0 <c>1x</c> hardware GPU device backend for Linux (Wayland/X11 EGL)
/// and Android (<c>ANativeWindow</c> EGL). Compiles <see cref="GpuShaders.GlslEs300VertexSource"/> and
/// <see cref="GpuShaders.GlslEs300FragmentSource"/> onto single-sample framebuffers with zero MSAA and
/// zero depth/stencil attachments.
/// </summary>
internal sealed unsafe class UnixOpenGlesGpuDevice : IGpuDeviceBackend
{
    // OpenGL ES 3.0 specification constants (GLES3/gl3.h)
    private const uint GL_COLOR_BUFFER_BIT = 0x00004000u;
    private const uint GL_TRIANGLE_STRIP = 0x0005u;
    private const uint GL_ONE = 1u;
    private const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303u;
    private const uint GL_FUNC_ADD = 0x8006u;

    private const uint GL_CULL_FACE = 0x0B44u;
    private const uint GL_DEPTH_TEST = 0x0B71u;
    private const uint GL_STENCIL_TEST = 0x0B90u;
    private const uint GL_BLEND = 0x0BE2u;
    private const uint GL_SCISSOR_TEST = 0x0C11u;

    private const uint GL_UNPACK_ROW_LENGTH = 0x0CF2u;
    private const uint GL_UNPACK_ALIGNMENT = 0x0CF5u;
    private const uint GL_PACK_ALIGNMENT = 0x0D05u;

    private const uint GL_TEXTURE_2D = 0x0DE1u;
    private const uint GL_UNSIGNED_BYTE = 0x1401u;
    private const uint GL_FLOAT = 0x1406u;
    private const uint GL_RED = 0x1903u;
    private const uint GL_RGBA = 0x1908u;

    private const uint GL_NEAREST = 0x2600u;
    private const uint GL_LINEAR = 0x2601u;
    private const uint GL_TEXTURE_MAG_FILTER = 0x2800u;
    private const uint GL_TEXTURE_MIN_FILTER = 0x2801u;
    private const uint GL_TEXTURE_WRAP_S = 0x2802u;
    private const uint GL_TEXTURE_WRAP_T = 0x2803u;
    private const uint GL_CLAMP_TO_EDGE = 0x812Fu;

    private const uint GL_RGBA8 = 0x8058u;
    private const uint GL_R8 = 0x8229u;
    private const uint GL_RGBA32F = 0x8814u;

    private const uint GL_TEXTURE0 = 0x84C0u;
    private const uint GL_ARRAY_BUFFER = 0x8892u;
    private const uint GL_DYNAMIC_DRAW = 0x88E8u;
    private const uint GL_UNIFORM_BUFFER = 0x8A11u;

    private const uint GL_FRAGMENT_SHADER = 0x8B30u;
    private const uint GL_VERTEX_SHADER = 0x8B31u;
    private const uint GL_COMPILE_STATUS = 0x8B81u;
    private const uint GL_LINK_STATUS = 0x8B82u;
    private const uint GL_ACTIVE_UNIFORMS = 0x8B86u;
    private const uint GL_ACTIVE_ATTRIBUTES = 0x8B89u;
    private const uint GL_ACTIVE_UNIFORM_BLOCKS = 0x8A36u;

    private const uint GL_SAMPLER_2D = 0x8B5Eu;
    private const uint GL_FRAMEBUFFER = 0x8D40u;
    private const uint GL_COLOR_ATTACHMENT0 = 0x8CE0u;
    private const uint GL_FRAMEBUFFER_COMPLETE = 0x8CD5u;

    private const int InstanceStructStride = 128;
    private const int PaddedUniformBufferSize = 96;
    private const int TrimInstanceCapacityThreshold = 512;

    private static readonly string[] s_unixGlesLibraryCandidates = ["libGLESv2.so.2", "libGLESv2.so", "libGLESv3.so"];

    private readonly Lock _lock = new();
    private readonly Dictionary<ulong, GlTextureEntry> _textures = [];
    private readonly List<GlOffscreenEntry> _offscreenLayers = [];
    private ulong _nextTextureHandle;

    private INativeOpenGlesFramebufferProvider? _provider;
    private INativeOpenGlesFramebufferProvider? _detachedContextProvider;
    private bool _ownsProvider;
    private nint _fallbackGlesLibrary;
    private GlDispatchTable _gl;
    private uint _deviceGeneration = 1u;
    private bool _hasGlContext;

    private uint _program;
    private uint _vao;
    private uint _ubo;
    private uint _rootInstanceVbo;
    private int _rootInstanceVboCap;
    private uint _offscreenInstanceVbo;
    private int _offscreenInstanceVboCap;
    private uint _rootInstanceTex;
    private int _rootInstanceTexCap;
    private uint _offscreenInstanceTex;
    private int _offscreenInstanceTexCap;

    private uint _linearSampler;
    private uint _pointSampler;
    private uint _defaultR8Tex;
    private uint _defaultRgbaTex;

    // Introspected GLES 3.0 shader bindings
    private bool _usesUniformBlock;
    private bool _usesVertexAttribInstances;
    private bool _usesTextureInstances;
    private readonly int[] _instanceAttribLocs = [-1, -1, -1, -1, -1, -1, -1, -1];
    private int _locViewport = -1;
    private int _locSecondaryClipRect = -1;
    private int _locSecondaryClipRadii = -1;
    private int _locOptions = -1;
    private int _locTertiaryDiffRect = -1;
    private int _locBaseInstance = -1;
    private int _instanceTexUnit;
    private int _r8TexUnit = 1;
    private int _rgbaTexUnit = 2;
    private int _activeTexUnit = 3;

    private uint _r8Tex;
    private int _r8Width;
    private int _r8Height;
    private uint _r8Version;
    private byte[]? _r8ShadowCopy;

    private uint _rgbaTex;
    private int _rgbaWidth;
    private int _rgbaHeight;
    private uint _rgbaVersion;
    private byte[]? _rgbaShadowCopy;

    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private bool _preferUncappedPresent;
    private bool _isAttached;
    private bool _disposed;

    private readonly record struct GlTextureEntry(uint Texture, int Width, int Height);

    private struct GlOffscreenEntry
    {
        public uint Fbo;
        public uint Texture;
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential, Size = PaddedUniformBufferSize)]
    private struct PaddedBatchUniforms
    {
        public GpuBatchUniforms Uniforms;
    }

    private struct GlDispatchTable
    {
        public delegate* unmanaged[Cdecl]<uint, void> Enable;
        public delegate* unmanaged[Cdecl]<uint, void> Disable;
        public delegate* unmanaged[Cdecl]<uint, uint, uint, uint, void> BlendFuncSeparate;
        public delegate* unmanaged[Cdecl]<uint, uint, void> BlendEquationSeparate;
        public delegate* unmanaged[Cdecl]<int, int, int, int, void> Viewport;
        public delegate* unmanaged[Cdecl]<float, float, float, float, void> ClearColor;
        public delegate* unmanaged[Cdecl]<uint, void> Clear;
        public delegate* unmanaged[Cdecl]<uint, int, void> PixelStorei;
        public delegate* unmanaged[Cdecl]<int, int, int, int, uint, uint, void*, void> ReadPixels;

        public delegate* unmanaged[Cdecl]<uint, uint> CreateShader;
        public delegate* unmanaged[Cdecl]<uint, int, byte**, int*, void> ShaderSource;
        public delegate* unmanaged[Cdecl]<uint, void> CompileShader;
        public delegate* unmanaged[Cdecl]<uint, uint, int*, void> GetShaderiv;
        public delegate* unmanaged[Cdecl]<uint, void> DeleteShader;

        public delegate* unmanaged[Cdecl]<uint> CreateProgram;
        public delegate* unmanaged[Cdecl]<uint, uint, void> AttachShader;
        public delegate* unmanaged[Cdecl]<uint, void> LinkProgram;
        public delegate* unmanaged[Cdecl]<uint, uint, int*, void> GetProgramiv;
        public delegate* unmanaged[Cdecl]<uint, void> UseProgram;
        public delegate* unmanaged[Cdecl]<uint, void> DeleteProgram;

        public delegate* unmanaged[Cdecl]<uint, byte*, int> GetUniformLocation;
        public delegate* unmanaged[Cdecl]<uint, uint, int, int*, int*, uint*, byte*, void> GetActiveUniform;
        public delegate* unmanaged[Cdecl]<uint, byte*, uint> GetUniformBlockIndex;
        public delegate* unmanaged[Cdecl]<uint, uint, uint, void> UniformBlockBinding;
        public delegate* unmanaged[Cdecl]<int, int, void> Uniform1i;
        public delegate* unmanaged[Cdecl]<int, int, float*, void> Uniform4fv;
        public delegate* unmanaged[Cdecl]<uint, byte*, int> GetAttribLocation;

        public delegate* unmanaged[Cdecl]<int, uint*, void> GenVertexArrays;
        public delegate* unmanaged[Cdecl]<uint, void> BindVertexArray;
        public delegate* unmanaged[Cdecl]<int, uint*, void> DeleteVertexArrays;
        public delegate* unmanaged[Cdecl]<uint, void> EnableVertexAttribArray;
        public delegate* unmanaged[Cdecl]<uint, int, uint, byte, int, nint, void> VertexAttribPointer;
        public delegate* unmanaged[Cdecl]<uint, uint, void> VertexAttribDivisor;

        public delegate* unmanaged[Cdecl]<int, uint*, void> GenBuffers;
        public delegate* unmanaged[Cdecl]<uint, uint, void> BindBuffer;
        public delegate* unmanaged[Cdecl]<uint, uint, uint, void> BindBufferBase;
        public delegate* unmanaged[Cdecl]<uint, nint, void*, uint, void> BufferData;
        public delegate* unmanaged[Cdecl]<uint, nint, nint, void*, void> BufferSubData;
        public delegate* unmanaged[Cdecl]<int, uint*, void> DeleteBuffers;

        public delegate* unmanaged[Cdecl]<uint, void> ActiveTexture;
        public delegate* unmanaged[Cdecl]<int, uint*, void> GenTextures;
        public delegate* unmanaged[Cdecl]<uint, uint, void> BindTexture;
        public delegate* unmanaged[Cdecl]<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
        public delegate* unmanaged[Cdecl]<uint, int, int, int, int, int, uint, uint, void*, void> TexSubImage2D;
        public delegate* unmanaged[Cdecl]<uint, uint, int, void> TexParameteri;
        public delegate* unmanaged[Cdecl]<int, uint*, void> DeleteTextures;

        public delegate* unmanaged[Cdecl]<int, uint*, void> GenSamplers;
        public delegate* unmanaged[Cdecl]<uint, uint, void> BindSampler;
        public delegate* unmanaged[Cdecl]<uint, uint, int, void> SamplerParameteri;
        public delegate* unmanaged[Cdecl]<int, uint*, void> DeleteSamplers;

        public delegate* unmanaged[Cdecl]<int, uint*, void> GenFramebuffers;
        public delegate* unmanaged[Cdecl]<uint, uint, void> BindFramebuffer;
        public delegate* unmanaged[Cdecl]<uint, uint, uint, uint, int, void> FramebufferTexture2D;
        public delegate* unmanaged[Cdecl]<uint, uint> CheckFramebufferStatus;
        public delegate* unmanaged[Cdecl]<int, uint*, void> DeleteFramebuffers;

        public delegate* unmanaged[Cdecl]<uint, int, int, int, void> DrawArraysInstanced;
    }

    internal UnixOpenGlesGpuDevice(bool preferUncappedPresent)
    {
        _preferUncappedPresent = preferUncappedPresent;
    }

    internal void BindProviderForLifecycleTest(INativeOpenGlesFramebufferProvider provider)
    {
        lock (_lock)
        {
            if (provider.MakeCurrent())
            {
                _provider = provider;
                _ownsProvider = false;
                _isAttached = true;
            }
        }
    }

    public string ApiName => "OpenGL ES 3.0";

    public string PlatformLabel => OperatingSystem.IsAndroid()
        ? "Android-GLES3"
        : (OperatingSystem.IsLinux() ? "Linux-GLES3" : "OpenGLES3");

    public bool IsLiveHardware => !_disposed && _isAttached && _hasGlContext && _provider is not null;

    public bool HasLiveDeviceContext => !_disposed && _hasGlContext && (_provider is not null || _detachedContextProvider is not null);

    public uint DeviceGeneration => Volatile.Read(ref _deviceGeneration);

    public bool SupportsFrameCapture => !_disposed && _isAttached && _hasGlContext && _provider is not null;

    public static bool TryCreate(
        in NativeRenderSurface surface,
        bool preferUncappedPresent,
        [NotNullWhen(true)] out UnixOpenGlesGpuDevice? device)
    {
        device = null;
        var hasProviderOrFactory = surface.OpenGlesProvider is not null || surface.OpenGlesFallbackFactory is not null;
        if (!hasProviderOrFactory)
        {
            return false;
        }

        var instance = new UnixOpenGlesGpuDevice(preferUncappedPresent);
        instance.AttachOrReattachSurface(in surface);
        if (!instance._isAttached || !instance._hasGlContext)
        {
            instance.Dispose();
            return false;
        }

        device = instance;
        return true;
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

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;

            if ((_physicalWidth <= 0 || _physicalHeight <= 0) && _hasGlContext && _provider is not null && _provider.MakeCurrent())
            {
                ReleaseOffscreenLayersLocked();
            }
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
            DetachSurfaceKeepContextLocked();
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

            var nextW = Math.Max(0, surface.PhysicalWidth);
            var nextH = Math.Max(0, surface.PhysicalHeight);
            var nextScale = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;
            _ = _preferUncappedPresent;

            var provider = surface.OpenGlesProvider;
            var ownsProvider = false;
            if (provider is null && surface.OpenGlesFallbackFactory is not null)
            {
                provider = surface.OpenGlesFallbackFactory();
                ownsProvider = provider is not null;
            }

            // Fast surface rebind when reattaching the same external context-preserving provider (e.g. Android EGLContext kept alive across SurfaceDestroyed/SurfaceCreated).
            var preservedProvider = _provider ?? _detachedContextProvider;
            if (!ownsProvider
                && !_ownsProvider
                && _hasGlContext
                && _program != 0u
                && provider is not null
                && ReferenceEquals(provider, preservedProvider))
            {
                _provider?.ReleaseCurrent();
                _physicalWidth = nextW;
                _physicalHeight = nextH;
                _scaleFactor = nextScale;

                if (provider.MakeCurrent())
                {
                    _provider = provider;
                    _detachedContextProvider = null;
                    _ownsProvider = false;
                    _isAttached = true;
                    _gl.UseProgram(_program);
                    if (_vao != 0u)
                    {
                        _gl.BindVertexArray(_vao);
                    }
                    return;
                }
            }

            var hadLiveContext = _hasGlContext;
            FullTeardownAndDisposeProviderLocked();
            if (hadLiveContext)
            {
                Volatile.Write(ref _deviceGeneration, _deviceGeneration + 1u);
            }

            _physicalWidth = nextW;
            _physicalHeight = nextH;
            _scaleFactor = nextScale;

            if (provider is null || !provider.MakeCurrent())
            {
                if (ownsProvider)
                {
                    provider?.Dispose();
                }
                return;
            }

            _provider = provider;
            _ownsProvider = ownsProvider;

            if (!TryLoadGlDispatchLocked(provider) || !TryInitializeGlPipelineLocked())
            {
                FullTeardownAndDisposeProviderLocked();
                return;
            }

            _hasGlContext = true;
            _isAttached = true;

            // Re-upload preserved atlas snapshots when building a fresh GL context
            if (_r8ShadowCopy is not null && _r8Width > 0 && _r8Height > 0)
            {
                UploadR8AtlasLocked(_r8Width, _r8Height, _r8ShadowCopy, 0, 0, _r8Width, _r8Height, fullRecreate: true);
            }

            if (_rgbaShadowCopy is not null && _rgbaWidth > 0 && _rgbaHeight > 0)
            {
                UploadRgbaAtlasLocked(_rgbaWidth, _rgbaHeight, _rgbaShadowCopy, 0, 0, _rgbaWidth, _rgbaHeight, fullRecreate: true);
            }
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

            if (!_hasGlContext || _provider is null || !_provider.MakeCurrent())
            {
                _r8Width = width;
                _r8Height = height;
                _r8Version = version;
                return;
            }

            if (_r8Tex != 0u && _r8Width == width && _r8Height == height && _r8Version == version && dirtyW <= 0)
            {
                return;
            }

            var fullRecreate = _r8Tex == 0u || _r8Width != width || _r8Height != height;
            UploadR8AtlasLocked(width, height, fullPixels, dirtyX, dirtyY, dirtyW, dirtyH, fullRecreate);
            _r8Width = width;
            _r8Height = height;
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

            if (!_hasGlContext || _provider is null || !_provider.MakeCurrent())
            {
                _rgbaWidth = width;
                _rgbaHeight = height;
                _rgbaVersion = version;
                return;
            }

            if (_rgbaTex != 0u && _rgbaWidth == width && _rgbaHeight == height && _rgbaVersion == version && dirtyW <= 0)
            {
                return;
            }

            var fullRecreate = _rgbaTex == 0u || _rgbaWidth != width || _rgbaHeight != height;
            UploadRgbaAtlasLocked(width, height, fullPixels, dirtyX, dirtyY, dirtyW, dirtyH, fullRecreate);
            _rgbaWidth = width;
            _rgbaHeight = height;
            _rgbaVersion = version;
        }
    }

    public ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888)
    {
        if (width <= 0 || height <= 0 || premultipliedRgba8888.Length < width * height * 4)
        {
            return 0UL;
        }

        lock (_lock)
        {
            if (_disposed || !_hasGlContext || _provider is null || !_provider.MakeCurrent())
            {
                return 0UL;
            }

            _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);
            _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);

            if (existingHandle != 0UL && _textures.TryGetValue(existingHandle, out var existing))
            {
                if (existing.Width == width && existing.Height == height && existing.Texture != 0u)
                {
                    _gl.BindTexture(GL_TEXTURE_2D, existing.Texture);
                    fixed (byte* p = premultipliedRgba8888)
                    {
                        _gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, p);
                    }
                    return existingHandle;
                }

                var oldTex = existing.Texture;
                _gl.DeleteTextures(1, &oldTex);
                _ = _textures.Remove(existingHandle);
            }

            uint tex = 0u;
            _gl.GenTextures(1, &tex);
            if (tex == 0u)
            {
                return 0UL;
            }

            _gl.BindTexture(GL_TEXTURE_2D, tex);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            fixed (byte* p = premultipliedRgba8888)
            {
                _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
            }

            var handle = existingHandle != 0UL ? existingHandle : ++_nextTextureHandle;
            if (handle > _nextTextureHandle)
            {
                _nextTextureHandle = handle;
            }
            _textures[handle] = new GlTextureEntry(tex, width, height);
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
            if (_textures.Remove(textureHandle, out var entry)
                && entry.Texture != 0u
                && _hasGlContext
                && _provider is not null
                && _provider.MakeCurrent())
            {
                var tex = entry.Texture;
                _gl.DeleteTextures(1, &tex);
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

        lock (_lock)
        {
            if (_disposed || !_isAttached || !_hasGlContext || _provider is null)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("OpenGL ES 3.0 context is detached or disposed.");
                }
                return false;
            }

            var viewW = viewportPhysicalWidth > 0 ? viewportPhysicalWidth : _physicalWidth;
            var viewH = viewportPhysicalHeight > 0 ? viewportPhysicalHeight : _physicalHeight;
            if (viewW <= 0 || viewH <= 0)
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("OpenGL ES viewport dimensions are zero.");
                }
                return false;
            }

            if (!_provider.MakeCurrent())
            {
                if (captureFrame)
                {
                    capturedFrame = FrameCaptureResult.Failure("INativeOpenGlesFramebufferProvider.MakeCurrent returned false.");
                }
                return false;
            }

            _gl.Disable(GL_DEPTH_TEST);
            _gl.Disable(GL_STENCIL_TEST);
            _gl.Disable(GL_CULL_FACE);
            _gl.Disable(GL_SCISSOR_TEST);
            _gl.Enable(GL_BLEND);
            _gl.BlendEquationSeparate(GL_FUNC_ADD, GL_FUNC_ADD);
            _gl.BlendFuncSeparate(GL_ONE, GL_ONE_MINUS_SRC_ALPHA, GL_ONE, GL_ONE_MINUS_SRC_ALPHA);

            _gl.UseProgram(_program);
            _gl.BindVertexArray(_vao);

            if (_usesUniformBlock && _ubo != 0u)
            {
                _gl.BindBufferBase(GL_UNIFORM_BUFFER, 0u, _ubo);
            }

            var r8Tex = _r8Tex != 0u ? _r8Tex : _defaultR8Tex;
            var rgbaTex = _rgbaTex != 0u ? _rgbaTex : _defaultRgbaTex;

            BindTextureAndSamplerLocked(_r8TexUnit, r8Tex, _linearSampler);
            BindTextureAndSamplerLocked(_rgbaTexUnit, rgbaTex, _linearSampler);

            // 1. Offscreen 1x RGBA8 SaveLayer FBO passes
            if (!offscreenPasses.IsEmpty && !offscreenInstances.IsEmpty)
            {
                UploadInstanceStreamLocked(
                    offscreenInstances,
                    ref _offscreenInstanceVbo,
                    ref _offscreenInstanceVboCap,
                    ref _offscreenInstanceTex,
                    ref _offscreenInstanceTexCap);

                for (var p = 0; p < offscreenPasses.Length; p++)
                {
                    var pass = offscreenPasses[p];
                    if (pass.LayerIndex < 0 || pass.PhysicalWidth <= 0 || pass.PhysicalHeight <= 0)
                    {
                        continue;
                    }

                    if (!EnsureOffscreenTargetLocked(pass.LayerIndex, pass.PhysicalWidth, pass.PhysicalHeight, out var target))
                    {
                        continue;
                    }

                    BindTextureAndSamplerLocked(_activeTexUnit, rgbaTex, _linearSampler);
                    _gl.BindFramebuffer(GL_FRAMEBUFFER, target.Fbo);
                    _gl.Viewport(0, 0, pass.PhysicalWidth, pass.PhysicalHeight);
                    _gl.ClearColor(0f, 0f, 0f, 0f);
                    _gl.Clear(GL_COLOR_BUFFER_BIT);

                    if (pass.BatchCount > 0
                        && pass.BatchStart >= 0
                        && pass.BatchStart + pass.BatchCount <= allBatches.Length)
                    {
                        ExecuteBatchesLocked(
                            _offscreenInstanceVbo,
                            _offscreenInstanceTex,
                            rgbaTex,
                            allBatches.Slice(pass.BatchStart, pass.BatchCount));
                    }
                }
            }

            // 2. Main framebuffer pass
            _gl.BindFramebuffer(GL_FRAMEBUFFER, (uint)_provider.FramebufferHandle);
            _gl.Viewport(0, 0, viewW, viewH);

            var ca = ((clearColorRgba >> 24) & 0xFFu) / 255f;
            var cr = (((clearColorRgba >> 16) & 0xFFu) / 255f) * ca;
            var cg = (((clearColorRgba >> 8) & 0xFFu) / 255f) * ca;
            var cb = ((clearColorRgba & 0xFFu) / 255f) * ca;
            _gl.ClearColor(cr, cg, cb, ca);
            _gl.Clear(GL_COLOR_BUFFER_BIT);

            if (rootBatchCount > 0
                && !rootInstances.IsEmpty
                && rootBatchStart >= 0
                && rootBatchStart + rootBatchCount <= allBatches.Length)
            {
                UploadInstanceStreamLocked(
                    rootInstances,
                    ref _rootInstanceVbo,
                    ref _rootInstanceVboCap,
                    ref _rootInstanceTex,
                    ref _rootInstanceTexCap);

                ExecuteBatchesLocked(
                    _rootInstanceVbo,
                    _rootInstanceTex,
                    rgbaTex,
                    allBatches.Slice(rootBatchStart, rootBatchCount));
            }

            if (captureFrame)
            {
                capturedFrame = ReadFramebufferPixelsLocked(viewW, viewH);
            }

            _provider.SwapBuffers();
            return true;
        }
    }

    public void TrimMemory()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _textures.TrimExcess();
            if (!_hasGlContext || _provider is null || !_provider.MakeCurrent())
            {
                return;
            }

            ReleaseOffscreenLayersLocked();

            if (_rootInstanceVboCap > TrimInstanceCapacityThreshold && _rootInstanceVbo != 0u)
            {
                var vbo = _rootInstanceVbo;
                _gl.DeleteBuffers(1, &vbo);
                _rootInstanceVbo = 0u;
                _rootInstanceVboCap = 0;
            }

            if (_offscreenInstanceVboCap > TrimInstanceCapacityThreshold && _offscreenInstanceVbo != 0u)
            {
                var vbo = _offscreenInstanceVbo;
                _gl.DeleteBuffers(1, &vbo);
                _offscreenInstanceVbo = 0u;
                _offscreenInstanceVboCap = 0;
            }

            if (_rootInstanceTexCap > TrimInstanceCapacityThreshold && _rootInstanceTex != 0u)
            {
                var tex = _rootInstanceTex;
                _gl.DeleteTextures(1, &tex);
                _rootInstanceTex = 0u;
                _rootInstanceTexCap = 0;
            }

            if (_offscreenInstanceTexCap > TrimInstanceCapacityThreshold && _offscreenInstanceTex != 0u)
            {
                var tex = _offscreenInstanceTex;
                _gl.DeleteTextures(1, &tex);
                _offscreenInstanceTex = 0u;
                _offscreenInstanceTexCap = 0;
            }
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
            FullTeardownAndDisposeProviderLocked();
            _r8ShadowCopy = null;
            _rgbaShadowCopy = null;

            if (_fallbackGlesLibrary != 0)
            {
                NativeLibrary.Free(_fallbackGlesLibrary);
                _fallbackGlesLibrary = 0;
            }
        }
    }

    private void DetachSurfaceKeepContextLocked()
    {
        if (!_ownsProvider && _hasGlContext && _provider is not null)
        {
            if (_provider.MakeCurrent())
            {
                ReleaseOffscreenLayersLocked();
            }
            else
            {
                _offscreenLayers.Clear();
            }

            _provider.ReleaseCurrent();
            _detachedContextProvider = _provider;
            _provider = null;
            _isAttached = false;
            return;
        }

        FullTeardownAndDisposeProviderLocked();
    }

    private void FullTeardownAndDisposeProviderLocked()
    {
        var previousProvider = _provider ?? _detachedContextProvider;
        _provider = previousProvider;
        TeardownGlResourcesLocked();
        previousProvider?.ReleaseCurrent();
        if (_ownsProvider && previousProvider is not null)
        {
            previousProvider.Dispose();
        }
        _provider = null;
        _detachedContextProvider = null;
        _ownsProvider = false;
        _isAttached = false;
    }

    private void UploadR8AtlasLocked(
        int width,
        int height,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        bool fullRecreate)
    {
        _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 1);

        if (fullRecreate)
        {
            if (_r8Tex != 0u)
            {
                var old = _r8Tex;
                _gl.DeleteTextures(1, &old);
                _r8Tex = 0u;
            }

            uint tex = 0u;
            _gl.GenTextures(1, &tex);
            if (tex == 0u)
            {
                return;
            }

            _gl.BindTexture(GL_TEXTURE_2D, tex);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            fixed (byte* p = fullPixels)
            {
                _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_R8, width, height, 0, GL_RED, GL_UNSIGNED_BYTE, p);
            }
            _r8Tex = tex;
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
                _gl.BindTexture(GL_TEXTURE_2D, _r8Tex);
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, width);
                fixed (byte* p = fullPixels)
                {
                    _gl.TexSubImage2D(GL_TEXTURE_2D, 0, x0, y0, x1 - x0, y1 - y0, GL_RED, GL_UNSIGNED_BYTE, p + ((y0 * width) + x0));
                }
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            }
        }
    }

    private void UploadRgbaAtlasLocked(
        int width,
        int height,
        ReadOnlySpan<byte> fullPixels,
        int dirtyX,
        int dirtyY,
        int dirtyW,
        int dirtyH,
        bool fullRecreate)
    {
        _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);

        if (fullRecreate)
        {
            if (_rgbaTex != 0u)
            {
                var old = _rgbaTex;
                _gl.DeleteTextures(1, &old);
                _rgbaTex = 0u;
            }

            uint tex = 0u;
            _gl.GenTextures(1, &tex);
            if (tex == 0u)
            {
                return;
            }

            _gl.BindTexture(GL_TEXTURE_2D, tex);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            fixed (byte* p = fullPixels)
            {
                _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
            }
            _rgbaTex = tex;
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
                _gl.BindTexture(GL_TEXTURE_2D, _rgbaTex);
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, width);
                fixed (byte* p = fullPixels)
                {
                    _gl.TexSubImage2D(
                        GL_TEXTURE_2D,
                        0,
                        x0,
                        y0,
                        x1 - x0,
                        y1 - y0,
                        GL_RGBA,
                        GL_UNSIGNED_BYTE,
                        p + (((y0 * width) + x0) * 4));
                }
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            }
        }
    }

    private void UploadInstanceStreamLocked(
        ReadOnlySpan<GpuPrimitiveInstance> instances,
        ref uint vbo,
        ref int vboCap,
        ref uint tex,
        ref int texCap)
    {
        var count = instances.Length;
        if (count <= 0)
        {
            return;
        }

        if (_usesVertexAttribInstances)
        {
            if (vbo == 0u || vboCap < count)
            {
                if (vbo != 0u)
                {
                    var old = vbo;
                    _gl.DeleteBuffers(1, &old);
                }
                uint created = 0u;
                _gl.GenBuffers(1, &created);
                vbo = created;
                vboCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, count));
                _gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
                _gl.BufferData(GL_ARRAY_BUFFER, (nint)(vboCap * InstanceStructStride), null, GL_DYNAMIC_DRAW);
            }
            else
            {
                _gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
            }

            fixed (GpuPrimitiveInstance* p = instances)
            {
                _gl.BufferSubData(GL_ARRAY_BUFFER, 0, (nint)(count * InstanceStructStride), p);
            }
        }

        if (_usesTextureInstances)
        {
            // Each GpuPrimitiveInstance is 8 vec4 texels (width = 8, height = capacity)
            if (tex == 0u || texCap < count)
            {
                if (tex != 0u)
                {
                    var old = tex;
                    _gl.DeleteTextures(1, &old);
                }
                uint created = 0u;
                _gl.GenTextures(1, &created);
                tex = created;
                texCap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, count));
                _gl.BindTexture(GL_TEXTURE_2D, tex);
                _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
                _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
                _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
                _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
                _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA32F, 8, texCap, 0, GL_RGBA, GL_FLOAT, null);
            }
            else
            {
                _gl.BindTexture(GL_TEXTURE_2D, tex);
                _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            }

            fixed (GpuPrimitiveInstance* p = instances)
            {
                _gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 8, count, GL_RGBA, GL_FLOAT, p);
            }
        }
    }

    private void ExecuteBatchesLocked(
        uint instanceVbo,
        uint instanceTex,
        uint rgbaTex,
        ReadOnlySpan<GpuDrawBatch> batches)
    {
        if (_usesTextureInstances && instanceTex != 0u)
        {
            BindTextureAndSamplerLocked(_instanceTexUnit, instanceTex, _pointSampler);
        }

        if (_usesVertexAttribInstances && instanceVbo != 0u)
        {
            _gl.BindBuffer(GL_ARRAY_BUFFER, instanceVbo);
        }

        for (var i = 0; i < batches.Length; i++)
        {
            ref readonly var batch = ref batches[i];
            if (batch.InstanceCount <= 0 || batch.InstanceStart < 0)
            {
                continue;
            }

            var padded = new PaddedBatchUniforms { Uniforms = batch.Uniforms };
            padded.Uniforms.Options.W = batch.TextureKind == GpuBatchTextureKind.OffscreenLayer ? 1f : 0f;
            if (_usesUniformBlock && _ubo != 0u)
            {
                _gl.BindBuffer(GL_UNIFORM_BUFFER, _ubo);
                _gl.BufferSubData(GL_UNIFORM_BUFFER, 0, PaddedUniformBufferSize, &padded);
            }

            if (_locViewport >= 0)
            {
                _gl.Uniform4fv(_locViewport, 1, (float*)&padded.Uniforms.Viewport);
            }
            if (_locSecondaryClipRect >= 0)
            {
                _gl.Uniform4fv(_locSecondaryClipRect, 1, (float*)&padded.Uniforms.SecondaryClipRect);
            }
            if (_locSecondaryClipRadii >= 0)
            {
                _gl.Uniform4fv(_locSecondaryClipRadii, 1, (float*)&padded.Uniforms.SecondaryClipRadii);
            }
            if (_locOptions >= 0)
            {
                _gl.Uniform4fv(_locOptions, 1, (float*)&padded.Uniforms.Options);
            }
            if (_locTertiaryDiffRect >= 0)
            {
                _gl.Uniform4fv(_locTertiaryDiffRect, 1, (float*)&padded.Uniforms.TertiaryDiffRect);
            }
            if (_locBaseInstance >= 0)
            {
                _gl.Uniform1i(_locBaseInstance, batch.InstanceStart);
            }

            if (_usesVertexAttribInstances && instanceVbo != 0u)
            {
                var baseByteOffset = (nint)batch.InstanceStart * InstanceStructStride;
                for (var a = 0; a < 8; a++)
                {
                    var loc = _instanceAttribLocs[a];
                    if (loc >= 0)
                    {
                        _gl.VertexAttribPointer((uint)loc, 4, GL_FLOAT, 0, InstanceStructStride, baseByteOffset + (a * 16));
                    }
                }
            }

            var activeTex = rgbaTex;
            if (batch.TextureKind == GpuBatchTextureKind.ExternalImage)
            {
                if (batch.TextureHandle == 0UL
                    || !_textures.TryGetValue(batch.TextureHandle, out var entry)
                    || entry.Texture == 0u)
                {
                    continue;
                }
                activeTex = entry.Texture;
            }
            else if (batch.TextureKind == GpuBatchTextureKind.OffscreenLayer)
            {
                if ((uint)batch.OffscreenLayerIndex >= (uint)_offscreenLayers.Count)
                {
                    continue;
                }
                var layerTex = _offscreenLayers[batch.OffscreenLayerIndex].Texture;
                if (layerTex == 0u)
                {
                    continue;
                }
                activeTex = layerTex;
            }

            var sampler = batch.UseNearestSampling ? _pointSampler : _linearSampler;
            BindTextureAndSamplerLocked(_activeTexUnit, activeTex, sampler);

            _gl.DrawArraysInstanced(GL_TRIANGLE_STRIP, 0, 4, batch.InstanceCount);
        }
    }

    private void BindTextureAndSamplerLocked(int unit, uint texture, uint sampler)
    {
        _gl.ActiveTexture(GL_TEXTURE0 + (uint)unit);
        _gl.BindTexture(GL_TEXTURE_2D, texture);
        if (_gl.BindSampler != null)
        {
            _gl.BindSampler((uint)unit, sampler);
        }
    }

    private FrameCaptureResult ReadFramebufferPixelsLocked(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return FrameCaptureResult.Failure("Invalid GLES capture dimensions.");
        }

        var rowBytes = checked(width * 4);
        var totalBytes = checked(rowBytes * height);
        var rawBottomUp = new byte[totalBytes];
        var topDown = new byte[totalBytes];

        _gl.PixelStorei(GL_PACK_ALIGNMENT, 1);
        fixed (byte* pRaw = rawBottomUp)
        {
            _gl.ReadPixels(0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pRaw);
        }

        // Flip OpenGL bottom-left origin rows into top-down CapturedFrame order
        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(rawBottomUp, (height - 1 - y) * rowBytes, topDown, y * rowBytes, rowBytes);
        }

        var format = _provider is { SurfacePixelFormat: NativeSurfacePixelFormat.Bgra8888 }
            ? CapturedPixelFormat.Bgra8888
            : CapturedPixelFormat.Rgba8888;
        return FrameCaptureResult.Success(new CapturedFrame(width, height, format, topDown));
    }

    private bool EnsureOffscreenTargetLocked(int layerIndex, int width, int height, out GlOffscreenEntry target)
    {
        while (_offscreenLayers.Count <= layerIndex)
        {
            _offscreenLayers.Add(default);
        }

        var current = _offscreenLayers[layerIndex];
        if (current.Fbo != 0u && current.Texture != 0u && current.Width == width && current.Height == height)
        {
            target = current;
            return true;
        }

        if (current.Fbo != 0u)
        {
            var oldFbo = current.Fbo;
            _gl.DeleteFramebuffers(1, &oldFbo);
        }
        if (current.Texture != 0u)
        {
            var oldTex = current.Texture;
            _gl.DeleteTextures(1, &oldTex);
        }

        uint tex = 0u;
        _gl.GenTextures(1, &tex);
        if (tex == 0u)
        {
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        _gl.BindTexture(GL_TEXTURE_2D, tex);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);

        uint fbo = 0u;
        _gl.GenFramebuffers(1, &fbo);
        if (fbo == 0u)
        {
            _gl.DeleteTextures(1, &tex);
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        _gl.BindFramebuffer(GL_FRAMEBUFFER, fbo);
        _gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, tex, 0);
        if (_gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
        {
            _gl.DeleteFramebuffers(1, &fbo);
            _gl.DeleteTextures(1, &tex);
            _offscreenLayers[layerIndex] = default;
            target = default;
            return false;
        }

        target = new GlOffscreenEntry { Fbo = fbo, Texture = tex, Width = width, Height = height };
        _offscreenLayers[layerIndex] = target;
        return true;
    }

    private void ReleaseOffscreenLayersLocked()
    {
        for (var i = 0; i < _offscreenLayers.Count; i++)
        {
            var entry = _offscreenLayers[i];
            if (entry.Fbo != 0u)
            {
                var fbo = entry.Fbo;
                _gl.DeleteFramebuffers(1, &fbo);
            }
            if (entry.Texture != 0u)
            {
                var tex = entry.Texture;
                _gl.DeleteTextures(1, &tex);
            }
        }
        _offscreenLayers.Clear();
    }

    private void TeardownGlResourcesLocked()
    {
        if (_hasGlContext && _provider is not null && _provider.MakeCurrent())
        {
            ReleaseOffscreenLayersLocked();

            foreach (var kvp in _textures)
            {
                if (kvp.Value.Texture != 0u)
                {
                    var tex = kvp.Value.Texture;
                    _gl.DeleteTextures(1, &tex);
                }
            }

            DeleteTextureIfValidLocked(ref _r8Tex);
            DeleteTextureIfValidLocked(ref _rgbaTex);
            DeleteTextureIfValidLocked(ref _defaultR8Tex);
            DeleteTextureIfValidLocked(ref _defaultRgbaTex);
            DeleteTextureIfValidLocked(ref _rootInstanceTex);
            DeleteTextureIfValidLocked(ref _offscreenInstanceTex);

            DeleteBufferIfValidLocked(ref _ubo);
            DeleteBufferIfValidLocked(ref _rootInstanceVbo);
            DeleteBufferIfValidLocked(ref _offscreenInstanceVbo);

            if (_gl.DeleteSamplers != null)
            {
                if (_linearSampler != 0u)
                {
                    var s = _linearSampler;
                    _gl.DeleteSamplers(1, &s);
                    _linearSampler = 0u;
                }
                if (_pointSampler != 0u)
                {
                    var s = _pointSampler;
                    _gl.DeleteSamplers(1, &s);
                    _pointSampler = 0u;
                }
            }

            if (_vao != 0u)
            {
                var vao = _vao;
                _gl.DeleteVertexArrays(1, &vao);
                _vao = 0u;
            }

            if (_program != 0u)
            {
                _gl.DeleteProgram(_program);
                _program = 0u;
            }
        }
        else
        {
            _offscreenLayers.Clear();
            _r8Tex = 0u;
            _rgbaTex = 0u;
            _defaultR8Tex = 0u;
            _defaultRgbaTex = 0u;
            _rootInstanceTex = 0u;
            _offscreenInstanceTex = 0u;
            _ubo = 0u;
            _rootInstanceVbo = 0u;
            _offscreenInstanceVbo = 0u;
            _linearSampler = 0u;
            _pointSampler = 0u;
            _vao = 0u;
            _program = 0u;
        }

        _textures.Clear();
        _rootInstanceVboCap = 0;
        _offscreenInstanceVboCap = 0;
        _rootInstanceTexCap = 0;
        _offscreenInstanceTexCap = 0;
        _hasGlContext = false;
    }

    private void DeleteTextureIfValidLocked(ref uint tex)
    {
        if (tex != 0u)
        {
            var id = tex;
            _gl.DeleteTextures(1, &id);
            tex = 0u;
        }
    }

    private void DeleteBufferIfValidLocked(ref uint buf)
    {
        if (buf != 0u)
        {
            var id = buf;
            _gl.DeleteBuffers(1, &id);
            buf = 0u;
        }
    }

    private bool TryInitializeGlPipelineLocked()
    {
        var vs = CompileShaderLocked(GL_VERTEX_SHADER, GpuShaders.GlslEs300VertexSource);
        if (vs == 0u)
        {
            return false;
        }

        var fs = CompileShaderLocked(GL_FRAGMENT_SHADER, GpuShaders.GlslEs300FragmentSource);
        if (fs == 0u)
        {
            _gl.DeleteShader(vs);
            return false;
        }

        var prog = _gl.CreateProgram();
        _gl.AttachShader(prog, vs);
        _gl.AttachShader(prog, fs);
        _gl.LinkProgram(prog);
        _gl.DeleteShader(vs);
        _gl.DeleteShader(fs);

        int linked = 0;
        _gl.GetProgramiv(prog, GL_LINK_STATUS, &linked);
        if (linked == 0)
        {
            _gl.DeleteProgram(prog);
            return false;
        }

        _program = prog;
        _gl.UseProgram(prog);

        uint vao = 0u;
        _gl.GenVertexArrays(1, &vao);
        if (vao == 0u)
        {
            return false;
        }
        _vao = vao;
        _gl.BindVertexArray(vao);

        IntrospectProgramBindingsLocked(prog);

        if (_usesUniformBlock)
        {
            uint ubo = 0u;
            _gl.GenBuffers(1, &ubo);
            if (ubo == 0u)
            {
                return false;
            }
            _ubo = ubo;
            _gl.BindBuffer(GL_UNIFORM_BUFFER, ubo);
            _gl.BufferData(GL_UNIFORM_BUFFER, PaddedUniformBufferSize, null, GL_DYNAMIC_DRAW);
            _gl.BindBufferBase(GL_UNIFORM_BUFFER, 0u, ubo);
        }

        if (_gl.GenSamplers != null && _gl.SamplerParameteri != null)
        {
            uint lin = 0u;
            uint pt = 0u;
            _gl.GenSamplers(1, &lin);
            _gl.GenSamplers(1, &pt);
            _linearSampler = lin;
            _pointSampler = pt;

            _gl.SamplerParameteri(lin, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            _gl.SamplerParameteri(lin, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            _gl.SamplerParameteri(lin, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            _gl.SamplerParameteri(lin, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);

            _gl.SamplerParameteri(pt, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
            _gl.SamplerParameteri(pt, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
            _gl.SamplerParameteri(pt, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            _gl.SamplerParameteri(pt, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        }

        // 1x1 fallback white R8 and RGBA8 textures
        uint defR8 = 0u;
        _gl.GenTextures(1, &defR8);
        _defaultR8Tex = defR8;
        _gl.BindTexture(GL_TEXTURE_2D, defR8);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 1);
        byte whiteR8 = 0xFF;
        _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_R8, 1, 1, 0, GL_RED, GL_UNSIGNED_BYTE, &whiteR8);

        uint defRgba = 0u;
        _gl.GenTextures(1, &defRgba);
        _defaultRgbaTex = defRgba;
        _gl.BindTexture(GL_TEXTURE_2D, defRgba);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        _gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);
        uint whiteRgba = 0xFFFF_FFFFu;
        _gl.TexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, &whiteRgba);

        return true;
    }

    private void IntrospectProgramBindingsLocked(uint prog)
    {
        _usesUniformBlock = false;
        _usesVertexAttribInstances = false;
        _usesTextureInstances = false;

        int numBlocks = 0;
        if (_gl.GetUniformBlockIndex != null && _gl.UniformBlockBinding != null)
        {
            _gl.GetProgramiv(prog, GL_ACTIVE_UNIFORM_BLOCKS, &numBlocks);
            if (numBlocks > 0)
            {
                _usesUniformBlock = true;
                _gl.UniformBlockBinding(prog, 0u, 0u);
            }
        }

        _locViewport = FindFirstUniformLocked(prog, "Viewport", "u_viewport", "uViewport");
        _locSecondaryClipRect = FindFirstUniformLocked(prog, "SecondaryClipRect", "u_secondaryClipRect", "uSecondaryClipRect");
        _locSecondaryClipRadii = FindFirstUniformLocked(prog, "SecondaryClipRadii", "u_secondaryClipRadii", "uSecondaryClipRadii");
        _locOptions = FindFirstUniformLocked(prog, "Options", "u_options", "uOptions");
        _locTertiaryDiffRect = FindFirstUniformLocked(prog, "TertiaryDiffRect", "u_tertiaryDiffRect", "uTertiaryDiffRect");
        _locBaseInstance = FindFirstUniformLocked(prog, "u_baseInstance", "uBaseInstance", "BaseInstance", "u_instanceStart", "InstanceStart");

        int activeAttribs = 0;
        _gl.GetProgramiv(prog, GL_ACTIVE_ATTRIBUTES, &activeAttribs);
        if (activeAttribs >= 8)
        {
            var foundCount = 0;
            for (var i = 0; i < 8; i++)
            {
                var loc = FindAttribLocked(prog, i);
                _instanceAttribLocs[i] = loc;
                if (loc >= 0)
                {
                    _gl.EnableVertexAttribArray((uint)loc);
                    _gl.VertexAttribDivisor((uint)loc, 1u);
                    foundCount++;
                }
            }
            _usesVertexAttribInstances = foundCount > 0;
        }

        int activeUniforms = 0;
        _gl.GetProgramiv(prog, GL_ACTIVE_UNIFORMS, &activeUniforms);
        var nameBuf = stackalloc byte[128];
        for (uint u = 0u; u < (uint)activeUniforms; u++)
        {
            int length = 0;
            int size = 0;
            uint type = 0u;
            _gl.GetActiveUniform(prog, u, 127, &length, &size, &type, nameBuf);
            if (length <= 0 || type != GL_SAMPLER_2D)
            {
                continue;
            }

            nameBuf[length] = 0;
            var name = Marshal.PtrToStringUTF8((nint)nameBuf, length) ?? string.Empty;
            var loc = _gl.GetUniformLocation(prog, nameBuf);
            if (loc < 0)
            {
                continue;
            }

            if (name.Contains("instance", StringComparison.OrdinalIgnoreCase)
                || name.Contains("prim", StringComparison.OrdinalIgnoreCase)
                || name.Equals("t0", StringComparison.OrdinalIgnoreCase))
            {
                _usesTextureInstances = true;
                _instanceTexUnit = 0;
                _gl.Uniform1i(loc, 0);
            }
            else if (name.Contains("r8", StringComparison.OrdinalIgnoreCase)
                || name.Contains("alpha", StringComparison.OrdinalIgnoreCase)
                || name.Contains("glyph", StringComparison.OrdinalIgnoreCase)
                || name.Equals("t1", StringComparison.OrdinalIgnoreCase))
            {
                _r8TexUnit = 1;
                _gl.Uniform1i(loc, 1);
            }
            else if (name.Contains("rgba", StringComparison.OrdinalIgnoreCase)
                || name.Contains("atlas", StringComparison.OrdinalIgnoreCase)
                || name.Contains("color", StringComparison.OrdinalIgnoreCase)
                || name.Equals("t2", StringComparison.OrdinalIgnoreCase))
            {
                _rgbaTexUnit = 2;
                _gl.Uniform1i(loc, 2);
            }
            else
            {
                _activeTexUnit = 3;
                _gl.Uniform1i(loc, 3);
            }
        }
    }

    private int FindAttribLocked(uint prog, int index)
    {
        string[] candidates = [$"a_v{index}", $"aV{index}", $"in_v{index}", $"v{index}", $"V{index}"];
        var buf = stackalloc byte[32];
        for (var i = 0; i < candidates.Length; i++)
        {
            var len = Encoding.ASCII.GetBytes(candidates[i].AsSpan(), new Span<byte>(buf, 31));
            buf[len] = 0;
            var loc = _gl.GetAttribLocation(prog, buf);
            if (loc >= 0)
            {
                return loc;
            }
        }

        return index;
    }

    private int FindFirstUniformLocked(uint prog, params ReadOnlySpan<string> names)
    {
        var buf = stackalloc byte[64];
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            if (name.Length >= 63)
            {
                continue;
            }
            var len = Encoding.ASCII.GetBytes(name.AsSpan(), new Span<byte>(buf, 63));
            buf[len] = 0;
            var loc = _gl.GetUniformLocation(prog, buf);
            if (loc >= 0)
            {
                return loc;
            }
        }

        return -1;
    }

    private uint CompileShaderLocked(uint shaderType, string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return 0u;
        }

        var shader = _gl.CreateShader(shaderType);
        if (shader == 0u)
        {
            return 0u;
        }

        var utf8 = Encoding.UTF8.GetBytes(source);
        var len = utf8.Length;
        fixed (byte* pSrc = utf8)
        {
            var ptr = pSrc;
            _gl.ShaderSource(shader, 1, &ptr, &len);
        }

        _gl.CompileShader(shader);
        int compiled = 0;
        _gl.GetShaderiv(shader, GL_COMPILE_STATUS, &compiled);
        if (compiled == 0)
        {
            _gl.DeleteShader(shader);
            return 0u;
        }

        return shader;
    }

    private bool TryLoadGlDispatchLocked(INativeOpenGlesFramebufferProvider provider)
    {
        if (_fallbackGlesLibrary == 0 && (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()))
        {
            for (var i = 0; i < s_unixGlesLibraryCandidates.Length; i++)
            {
                if (NativeLibrary.TryLoad(s_unixGlesLibraryCandidates[i], out _fallbackGlesLibrary))
                {
                    break;
                }
            }
        }

        nint Resolve(string name)
        {
            var ptr = provider.GetProcAddress(name);
            if (ptr == 0 && _fallbackGlesLibrary != 0 && NativeLibrary.TryGetExport(_fallbackGlesLibrary, name, out var fallback))
            {
                ptr = fallback;
            }
            return ptr;
        }

        _gl = new GlDispatchTable
        {
            Enable = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glEnable"),
            Disable = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glDisable"),
            BlendFuncSeparate = (delegate* unmanaged[Cdecl]<uint, uint, uint, uint, void>)Resolve("glBlendFuncSeparate"),
            BlendEquationSeparate = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glBlendEquationSeparate"),
            Viewport = (delegate* unmanaged[Cdecl]<int, int, int, int, void>)Resolve("glViewport"),
            ClearColor = (delegate* unmanaged[Cdecl]<float, float, float, float, void>)Resolve("glClearColor"),
            Clear = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glClear"),
            PixelStorei = (delegate* unmanaged[Cdecl]<uint, int, void>)Resolve("glPixelStorei"),
            ReadPixels = (delegate* unmanaged[Cdecl]<int, int, int, int, uint, uint, void*, void>)Resolve("glReadPixels"),

            CreateShader = (delegate* unmanaged[Cdecl]<uint, uint>)Resolve("glCreateShader"),
            ShaderSource = (delegate* unmanaged[Cdecl]<uint, int, byte**, int*, void>)Resolve("glShaderSource"),
            CompileShader = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glCompileShader"),
            GetShaderiv = (delegate* unmanaged[Cdecl]<uint, uint, int*, void>)Resolve("glGetShaderiv"),
            DeleteShader = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glDeleteShader"),

            CreateProgram = (delegate* unmanaged[Cdecl]<uint>)Resolve("glCreateProgram"),
            AttachShader = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glAttachShader"),
            LinkProgram = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glLinkProgram"),
            GetProgramiv = (delegate* unmanaged[Cdecl]<uint, uint, int*, void>)Resolve("glGetProgramiv"),
            UseProgram = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glUseProgram"),
            DeleteProgram = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glDeleteProgram"),

            GetUniformLocation = (delegate* unmanaged[Cdecl]<uint, byte*, int>)Resolve("glGetUniformLocation"),
            GetActiveUniform = (delegate* unmanaged[Cdecl]<uint, uint, int, int*, int*, uint*, byte*, void>)Resolve("glGetActiveUniform"),
            GetUniformBlockIndex = (delegate* unmanaged[Cdecl]<uint, byte*, uint>)Resolve("glGetUniformBlockIndex"),
            UniformBlockBinding = (delegate* unmanaged[Cdecl]<uint, uint, uint, void>)Resolve("glUniformBlockBinding"),
            Uniform1i = (delegate* unmanaged[Cdecl]<int, int, void>)Resolve("glUniform1i"),
            Uniform4fv = (delegate* unmanaged[Cdecl]<int, int, float*, void>)Resolve("glUniform4fv"),
            GetAttribLocation = (delegate* unmanaged[Cdecl]<uint, byte*, int>)Resolve("glGetAttribLocation"),

            GenVertexArrays = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glGenVertexArrays"),
            BindVertexArray = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glBindVertexArray"),
            DeleteVertexArrays = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glDeleteVertexArrays"),
            EnableVertexAttribArray = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glEnableVertexAttribArray"),
            VertexAttribPointer = (delegate* unmanaged[Cdecl]<uint, int, uint, byte, int, nint, void>)Resolve("glVertexAttribPointer"),
            VertexAttribDivisor = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glVertexAttribDivisor"),

            GenBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glGenBuffers"),
            BindBuffer = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glBindBuffer"),
            BindBufferBase = (delegate* unmanaged[Cdecl]<uint, uint, uint, void>)Resolve("glBindBufferBase"),
            BufferData = (delegate* unmanaged[Cdecl]<uint, nint, void*, uint, void>)Resolve("glBufferData"),
            BufferSubData = (delegate* unmanaged[Cdecl]<uint, nint, nint, void*, void>)Resolve("glBufferSubData"),
            DeleteBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glDeleteBuffers"),

            ActiveTexture = (delegate* unmanaged[Cdecl]<uint, void>)Resolve("glActiveTexture"),
            GenTextures = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glGenTextures"),
            BindTexture = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glBindTexture"),
            TexImage2D = (delegate* unmanaged[Cdecl]<uint, int, int, int, int, int, uint, uint, void*, void>)Resolve("glTexImage2D"),
            TexSubImage2D = (delegate* unmanaged[Cdecl]<uint, int, int, int, int, int, uint, uint, void*, void>)Resolve("glTexSubImage2D"),
            TexParameteri = (delegate* unmanaged[Cdecl]<uint, uint, int, void>)Resolve("glTexParameteri"),
            DeleteTextures = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glDeleteTextures"),

            GenSamplers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glGenSamplers"),
            BindSampler = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glBindSampler"),
            SamplerParameteri = (delegate* unmanaged[Cdecl]<uint, uint, int, void>)Resolve("glSamplerParameteri"),
            DeleteSamplers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glDeleteSamplers"),

            GenFramebuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glGenFramebuffers"),
            BindFramebuffer = (delegate* unmanaged[Cdecl]<uint, uint, void>)Resolve("glBindFramebuffer"),
            FramebufferTexture2D = (delegate* unmanaged[Cdecl]<uint, uint, uint, uint, int, void>)Resolve("glFramebufferTexture2D"),
            CheckFramebufferStatus = (delegate* unmanaged[Cdecl]<uint, uint>)Resolve("glCheckFramebufferStatus"),
            DeleteFramebuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Resolve("glDeleteFramebuffers"),

            DrawArraysInstanced = (delegate* unmanaged[Cdecl]<uint, int, int, int, void>)Resolve("glDrawArraysInstanced")
        };

        return _gl.CreateShader != null
            && _gl.CreateProgram != null
            && _gl.LinkProgram != null
            && _gl.GenVertexArrays != null
            && _gl.GenBuffers != null
            && _gl.GenTextures != null
            && _gl.GenFramebuffers != null
            && _gl.DrawArraysInstanced != null;
    }
}
